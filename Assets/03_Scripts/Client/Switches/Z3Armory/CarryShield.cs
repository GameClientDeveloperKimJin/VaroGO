using UnityEngine;
using UnityEngine.Rendering;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// Stage2 Z3 방패 (2026-12-09). E 줍기 / G 내려놓기. 던질 수 없다. 든 채로 점프·턱 매달리기·엎드려 기어가기 가능.
    /// - 2개가 있지만 한 번에 한 명만 가진다: 파트너가 이미 방패를 들고 있으면 줍지 못하고 안내가 뜬다 (방장이 한 번 더 확인).
    /// - 든 사람 앞의 방패 판을 지나는 불화살은 멈춘다 (ArrowLauncher가 BlocksSegment로 묻는다). 뒤에 붙어 선 파트너도 가려진다.
    /// - 엎드리면 등에 붙고 막지 않는다. 일어나면 다시 앞으로.
    /// - 2층 꽂는 곳에서 E = 꽂기 (Z3Armory). 꽂힌 방패는 그 자리에 고정.
    /// 어디에 붙는지는 든 사람의 위치·방향·엎드림(모두 이미 동기화됨)으로 모든 PC가 같게 계산한다.
    /// </summary>
    public class CarryShield : CarryItem
    {
        [Header("막는 판 (든 사람 기준)")]
        [Tooltip("판 크기: 폭, 높이 (m)")]
        [SerializeField] Vector2 plateSize = new Vector2(1.4f, 2.0f); // 2026-12-09 방패를 키에 맞게 키움 (보이는 방패 1.0×1.95m)
        [Tooltip("판 가운데가 발보다 이만큼 위 (m)")]
        [SerializeField] float plateHeight = 1.0f;
        [Tooltip("판이 몸 중심보다 이만큼 앞 (m)")]
        [SerializeField] float plateForward = 0.6f;

        [Header("왼손에 붙이기 (보이는 방패만. 막는 판 판정은 위 값으로 몸 기준)")]
        [Tooltip("왼손 뼈에서 방패 가운데까지 (몸 기준: 오른쪽, 위, 앞, m)")]
        [SerializeField] Vector3 handOffset = new Vector3(0.05f, 0.3f, 0.3f); // 2026-12-09: 머리가 방패를 뚫지 않게 앞으로, 바닥에 박히지 않게 위로
        [Tooltip("몸 방향 기준 방패 회전 (도). 0이면 바깥 면이 앞")]
        [SerializeField] Vector3 handEuler = Vector3.zero;

        [Header("엎드렸을 때 등")]
        [Tooltip("가슴(등) 뼈에서 방패 가운데까지 (몸 기준: 오른쪽, 위, 앞, m)")]
        [SerializeField] Vector3 backBoneOffset = new Vector3(0f, 0.04f, -0.2f);
        [Tooltip("엎드렸을 때 머리 쪽 끝을 드는 각도 (도). 뒤통수에 기대는 등껍질 모양")]
        [SerializeField] float backTilt = 12f;
        [Tooltip("뼈를 못 찾았을 때: 엎드린 몸 기준 등에 붙는 자리 (오른쪽, 위, 앞)")]
        [SerializeField] Vector3 backOffset = new Vector3(0f, 0.55f, -0.15f);

        [SerializeField] string onlyOneMessage = "방패는 한 명의 플레이어만 가질 수 있습니다.";

        Z3Armory armory;
        int index = -1;
        Renderer[] renderers;
        bool shadowOnly;
        bool wasLocked;

        public int Index => index;
        public void Bind(Z3Armory owner, int i) { armory = owner; index = i; }

        public override bool CanThrow => false;
        public override bool CarryAllowsJump => true;
        public override bool CarryAllowsLedge => true;
        public override bool CarryAllowsProne => true;
        public override string DropLabel => "내려놓기";
        public override string HeldUseLabel(PlayerController holder) => armory != null ? armory.ShieldUseLabel(holder) : null;
        public override bool Locked => armory != null && armory.IsInserted(this);

        protected override void Awake()
        {
            base.Awake();
            renderers = GetComponentsInChildren<Renderer>(true);
        }

        // 다른 방패를 나 아닌 사람이 들고 있나
        bool OtherShieldHeldBy(PlayerRole role, out PlayerRole other)
        {
            other = PlayerRole.None;
            foreach (var it in All)
            {
                if (it == this || !(it is CarryShield)) continue;
                var h = it.Holder;
                if (h != PlayerRole.None && h != role) { other = h; return true; }
            }
            return false;
        }

        public override bool CanPickUp(PlayerController who, out string reason)
        {
            reason = null;
            if (who != null && OtherShieldHeldBy(who.Role, out _)) { reason = onlyOneMessage; return false; }
            return true;
        }

        public override bool AllowPickUp(PlayerRole role) => !Locked && !OtherShieldHeldBy(role, out _);

        static Vector3 Flat(Transform t)
        {
            Vector3 f = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            return f.sqrMagnitude > 0.0001f ? f.normalized : Vector3.forward;
        }

        protected override void HoldPose(PlayerController holder, out Vector3 position, out Quaternion rotation)
        {
            Vector3 fwd = Flat(holder.transform);
            Vector3 feet = holder.transform.position;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Quaternion body = Quaternion.LookRotation(fwd);
            if (holder.IsProne)
            {
                // 등 위에 눕혀 붙인다: 바깥 면이 위, 방패 윗변이 머리 쪽. 가슴 뼈를 따라가 기어가는 동작과 같이 움직인다
                var back = holder.BackBone;
                Vector3 basePos = back != null ? back.position : feet;
                Vector3 off = back != null ? backBoneOffset : backOffset;
                position = basePos + right * off.x + Vector3.up * off.y + fwd * off.z;
                rotation = Quaternion.AngleAxis(-backTilt, right) * Quaternion.LookRotation(Vector3.up, fwd);
                return;
            }
            // 줍는 중(손이 바닥에 닿기 전)은 제자리, 그 뒤 왼손에 붙는다
            var hand = holder.LeftHandBone;
            if (hand != null)
            {
                if (!holder.HandReachedItem) { position = transform.position; rotation = transform.rotation; return; }
                position = hand.position + body * handOffset;
                rotation = body * Quaternion.Euler(handEuler);
                return;
            }
            position = feet + Vector3.up * plateHeight + fwd * plateForward;
            rotation = body;
        }

        /// <summary>
        /// 화살 구간 a→b가 이 방패 판에 막히나 (모든 PC에서 같은 계산). 막히면 맞은 점.
        /// 들려 있고, 든 사람이 엎드리거나 기절하지 않았을 때만 막는다
        /// </summary>
        public bool BlocksSegment(Vector3 a, Vector3 b, out Vector3 hit)
        {
            hit = default;
            var h = Holder;
            if (h == PlayerRole.None) return false;
            var holder = PlayerController.FindByRole(h);
            if (holder == null || holder.IsProne || holder.IsStunned || holder.IsDead) return false;
            Vector3 n = Flat(holder.transform);
            Vector3 c = holder.transform.position + Vector3.up * plateHeight + n * plateForward;
            float da = Vector3.Dot(a - c, n), db = Vector3.Dot(b - c, n);
            if ((da > 0f && db > 0f) || (da < 0f && db < 0f) || Mathf.Approximately(da, db)) return false;
            Vector3 p = a + (b - a) * (da / (da - db));
            Vector3 right = Vector3.Cross(Vector3.up, n);
            Vector3 d = p - c;
            if (Mathf.Abs(Vector3.Dot(d, right)) > plateSize.x * 0.5f || Mathf.Abs(d.y) > plateSize.y * 0.5f) return false;
            hit = p;
            return true;
        }

        public void RefreshLock()
        {
            ApplyPhysics();
            SnapToSocket();
        }

        void SnapToSocket()
        {
            if (armory == null || !Locked) return;
            armory.SocketPose(out var p, out var r);
            if (rb != null && !rb.isKinematic) rb.linearVelocity = rb.angularVelocity = Vector3.zero;
            if (rb != null) { rb.position = p; rb.rotation = r; }
            transform.SetPositionAndRotation(p, r);
        }

        protected override void LateUpdate()
        {
            bool locked = Locked;
            if (locked != wasLocked) { wasLocked = locked; ApplyPhysics(); }
            if (locked && Holder == PlayerRole.None) SnapToSocket();
            else base.LateUpdate();
            UpdateFirstPersonHide();
        }

        // 내가 엎드린 1인칭 화면에서는 내 몸처럼 그림자만 (ProneFirstPersonCamera와 같은 규칙)
        void UpdateFirstPersonHide()
        {
            var h = Holder;
            var holder = h != PlayerRole.None ? PlayerController.FindByRole(h) : null;
            bool want = holder != null && holder.IsLocal && holder.IsProne;
            if (want == shadowOnly || renderers == null) return;
            shadowOnly = want;
            foreach (var r in renderers)
                if (r != null) r.shadowCastingMode = want ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.cyan;
            Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(plateSize.x, plateSize.y, 0.05f));
        }
    }
}
