using System.Collections.Generic;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>줍기 요청을 받아도 되는지 묻는다. 상태(LocalCarryState·NetCarryState)가 권한 PC에서 확인한다</summary>
    public interface ICarryPickUpRule
    {
        bool AllowPickUp(PlayerRole role);
    }

    /// <summary>
    /// 들 수 있는 물건의 공통 바탕 (2026-12-09, Stage2 Z3 재구현 때 돌 전용 코드를 일반화).
    /// 돌(ThrowableStone)·상자(CarryCrate)·방패(CarryShield)가 상속한다.
    /// 누가 들었는지는 ICarryState(오프라인 LocalCarryState, 온라인 NetCarryState)로 공유하고,
    /// 바닥에 있을 때의 물리는 권한 PC(오프라인 = 나, 온라인 = 방장)만 돌린다. 위치는 NetworkTransform이 맞춘다.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public abstract class CarryItem : MonoBehaviour, ICarryPickUpRule
    {
        static readonly List<CarryItem> all = new List<CarryItem>();
        /// <summary>씬의 들 수 있는 물건 전부 (읽기 전용)</summary>
        public static IReadOnlyList<CarryItem> All => all;

        [Tooltip("이 거리보다 아래로 떨어지면 처음 자리로 돌아온다 (m)")]
        [SerializeField] protected float resetFallDistance = 25f;
        [Tooltip("상태 오브젝트. 비우면 자기 자신")]
        [SerializeField] protected GameObject stateObject;

        protected Rigidbody rb;
        protected Collider[] colliders;
        ICarryState state;
        bool subscribed;
        protected PlayerRole lastHolder;
        protected Vector3 startPos;
        protected Quaternion startRot;
        protected float radius = 0.25f;

        // ---------- 물건별 성질 (기본 = 돌) ----------
        /// <summary>E를 누르고 있다 떼면 던진다. 끄면 E는 레버 등 다른 상호작용으로 넘어간다</summary>
        public virtual bool CanThrow => true;
        /// <summary>줍기·놓기 때 몸을 숙이는 동작(PickUp/PutDown)을 쓰나. 큰 상자는 false → 숙이지 않고 바로 든 자세 (2026-12-10)</summary>
        public virtual bool BendToPickUp => true;
        /// <summary>든 동안 걷기 빠르기 배율</summary>
        public virtual float CarrySpeedMultiplier => 1f;
        /// <summary>든 동안 점프할 수 있나</summary>
        public virtual bool CarryAllowsJump => true;
        /// <summary>든 동안 턱 매달리기(붙잡기 점프 포함)를 할 수 있나</summary>
        public virtual bool CarryAllowsLedge => false;
        /// <summary>든 동안 엎드릴 수 있나</summary>
        public virtual bool CarryAllowsProne => false;
        /// <summary>
        /// 들고 있는 동안 E 안내 문구 (예: 방패 "꽂기"). null이면 던질 수 있으면 "던지기", 아니면 E 안내 없음.
        /// 실제 동작은 E가 PlayerController.Interacted로 넘어가 받는 쪽(꽂는 곳 등)이 한다
        /// </summary>
        public virtual string HeldUseLabel(PlayerController holder) => null;
        /// <summary>내려놓기(G) 안내 문구</summary>
        public virtual string DropLabel => "놓기";
        /// <summary>G 놓기 전 확인 (든 사람 PC). 안 되면 reason을 화면에 띄우고 놓지 않는다</summary>
        public virtual bool CanPutDown(PlayerController holder, out string reason) { reason = null; return true; }
        /// <summary>G로 놓을 정해진 자세 (Z3 상자 미리보기 등). false면 평소처럼 바닥에 내려놓는다. G를 누른 순간 한 번 묻는다</summary>
        public virtual bool PutDownPose(PlayerController holder, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            return false;
        }
        /// <summary>PutDownPose 자세로 손에서 놓기 직전 (든 사람 PC). 공유 상태에 놓기를 요청하는 곳</summary>
        public virtual void OnPutDownAt(PlayerController holder, Vector3 position, Quaternion rotation) { }
        /// <summary>줍기 전 확인. 안 되면 reason을 화면에 띄운다</summary>
        public virtual bool CanPickUp(PlayerController who, out string reason) { reason = null; return true; }
        /// <summary>권한 PC: 이 역할이 집어도 되나 (ICarryPickUpRule)</summary>
        public virtual bool AllowPickUp(PlayerRole role) => true;
        /// <summary>고정되어 다시 들 수 없음 (쌓는 칸에 놓인 상자, 꽂힌 방패 등). 모든 PC에서 같은 답</summary>
        public virtual bool Locked => false;
        /// <summary>권한 PC: 물리를 멈추고 제자리에 둘 상태 (돌이 발판에 박힘 등)</summary>
        protected virtual bool Frozen => Locked;

        public PlayerRole Holder => State != null ? State.Holder : PlayerRole.None;
        /// <summary>아무도 안 들고, 고정되지도 않아 주울 수 있는 상태</summary>
        public virtual bool Pickable => Holder == PlayerRole.None && !Locked;
        /// <summary>이 PC가 물리를 돌리는가 (오프라인 = 항상, 온라인 = 방장)</summary>
        public bool HasAuthority => State != null && State.HasAuthority;
        public Vector3 StartPosition => startPos;

        protected ICarryState State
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

        protected virtual void Awake()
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

        protected virtual void OnEnable()
        {
            all.Add(this);
            GameServices.Registered += ResetState;
        }

        protected virtual void OnDisable()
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

        /// <summary>바닥에 있고 누구도 들고 있지 않은 가장 가까운 물건</summary>
        public static CarryItem FindNearest(Vector3 position, float range)
        {
            CarryItem best = null;
            float bestSqr = range * range;
            foreach (var s in all)
            {
                if (s == null || !s.Pickable) continue;
                float d = (s.ClosestPoint(position) - position).sqrMagnitude;
                if (d > bestSqr) continue;
                best = s;
                bestSqr = d;
            }
            return best;
        }

        /// <summary>
        /// 바라보는 쪽(앞 반원)에 있는 가장 가까운 주울 수 있는 물건 (2026-12-09: 줍기 안내·E 줍기 모두 "물건 앞에서만").
        /// 아주 가까우면(0.3m 안) 방향을 따지지 않는다
        /// </summary>
        public static CarryItem FindNearestInFront(Vector3 position, Vector3 forward, float range)
        {
            Vector3 fwd = Vector3.ProjectOnPlane(forward, Vector3.up);
            fwd = fwd.sqrMagnitude > 0.0001f ? fwd.normalized : Vector3.forward;
            CarryItem best = null;
            float bestSqr = range * range;
            foreach (var s in all)
            {
                if (s == null || !s.Pickable) continue;
                Vector3 d = s.ClosestPoint(position) - position;
                float sqr = d.sqrMagnitude;
                if (sqr > bestSqr) continue;
                d.y = 0f;
                if (d.sqrMagnitude > 0.09f && Vector3.Dot(fwd, d.normalized) < 0f) continue; // 등 뒤·옆 뒤
                best = s;
                bestSqr = sqr;
            }
            return best;
        }

        /// <summary>줍기 거리 재는 점. 큰 물건(상자)은 겉면까지</summary>
        protected virtual Vector3 ClosestPoint(Vector3 from) => transform.position;

        /// <summary>물건 위 상호작용 표시 자리</summary>
        public virtual Vector3 PromptPoint
        {
            get
            {
                var r = GetComponentInChildren<Renderer>();
                return r != null ? r.bounds.center : transform.position;
            }
        }

        public void RequestPickUp(PlayerRole role) => State?.RequestPickUp(role);
        public void RequestThrow(PlayerRole role, Vector3 origin, Vector3 velocity) => State?.RequestThrow(role, origin, velocity);

        protected virtual void OnHolderChanged()
        {
            var h = Holder;
            if (h != PlayerRole.None) lastHolder = h;
            ApplyPhysics();
        }

        /// <summary>권한 PC에서 바닥에 있을 때만 물리. 들고 있는 동안은 충돌 끔</summary>
        protected void ApplyPhysics()
        {
            if (rb == null) return;
            bool held = Holder != PlayerRole.None;
            bool authority = State != null && State.HasAuthority;
            bool dynamic = authority && !held && !Frozen;
            if (rb.isKinematic == dynamic)
            {
                if (!rb.isKinematic) rb.linearVelocity = rb.angularVelocity = Vector3.zero;
                rb.isKinematic = !dynamic;
            }
            rb.interpolation = authority ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;
            foreach (var c in colliders)
                if (c != null) c.enabled = !held;
        }

        protected virtual void OnThrown(Vector3 origin, Vector3 velocity)
        {
            if (State == null || !State.HasAuthority) return;
            ApplyPhysics();
            rb.position = origin;
            transform.position = origin;
            if (rb.isKinematic) return; // 고정된 물건(놓인 상자 등)은 속도를 주지 않는다
            rb.linearVelocity = velocity;
            rb.angularVelocity = ThrowSpin(velocity);
        }

        /// <summary>던질 때 도는 빠르기</summary>
        protected virtual Vector3 ThrowSpin(Vector3 velocity) => Random.insideUnitSphere * 4f;

        /// <summary>든 사람에게 붙는 자리·방향 (기본: 손)</summary>
        protected virtual void HoldPose(PlayerController holder, out Vector3 position, out Quaternion rotation)
        {
            position = holder.CarryPointFor(transform.position);
            rotation = holder.transform.rotation;
        }

        protected virtual void LateUpdate()
        {
            var h = Holder;
            if (h != PlayerRole.None)
            {
                var holder = PlayerController.FindByRole(h);
                if (holder != null)
                {
                    HoldPose(holder, out var p, out var r);
                    transform.SetPositionAndRotation(p, r);
                    if (rb.isKinematic) rb.position = transform.position;
                }
                return;
            }
            if (!UpdateGrounded()) return;
            if (State != null && State.HasAuthority && !Frozen && startPos.y - transform.position.y > resetFallDistance)
                ReturnToStart();
        }

        /// <summary>내려놓기·떨어뜨리기 직전 놓을 자리 조정 (든 사람 PC). 기본 = 그대로</summary>
        public virtual void AdjustPutDown(PlayerController holder, ref Vector3 origin) { }

        /// <summary>바닥에 있을 때 매 프레임. false면 떨어짐 검사를 건너뛴다</summary>
        protected virtual bool UpdateGrounded() => true;

        /// <summary>권한 PC: 처음 자리로 (떨어졌을 때·구역 리셋)</summary>
        public void ReturnToStart()
        {
            if (State == null || !State.HasAuthority || Holder != PlayerRole.None) return;
            if (rb != null && !rb.isKinematic) rb.linearVelocity = rb.angularVelocity = Vector3.zero;
            if (rb != null) { rb.position = startPos; rb.rotation = startRot; }
            transform.SetPositionAndRotation(startPos, startRot);
        }
    }
}
