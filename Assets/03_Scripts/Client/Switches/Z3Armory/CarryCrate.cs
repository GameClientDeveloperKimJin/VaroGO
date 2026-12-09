using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// Stage2 Z3 들어 나르는 상자 (2026-12-09). E 줍기 / G 내려놓기. 던질 수 없고, 든 동안 느려지고 점프할 수 없다.
    /// 쌓는 칸(Z3Armory) 근처에 내려놓으면 칸에 고정되어 다시 들 수 없다.
    /// 바닥에 있을 때 위치는 돌과 같이 권한 PC의 물리 + NetworkTransform.
    /// </summary>
    public class CarryCrate : CarryItem
    {
        [Tooltip("든 동안 걷기 빠르기 배율")]
        [SerializeField] float speedMultiplier = 0.7f;
        [Tooltip("든 자세: 상자 밑면이 발보다 이만큼 위 (m)")]
        [SerializeField] float holdHeight = 0.45f;
        [Tooltip("든 자세: 몸 겉면과 상자 앞쪽 면 사이 (m)")]
        [SerializeField] float holdGap = 0.1f;
        [Tooltip("두 손에 붙이기: 두 손 가운데에서 상자 가운데까지 (위, 앞, m). 좌우는 몸 가운데(+오른쪽 값). 손 뼈가 없으면 위 두 값으로 몸 앞")]
        [SerializeField] Vector3 handOffset = new Vector3(0f, 0.1f, 0.8f); // 2026-12-09: 상자 뒷면이 머리·손 앞에 오게 (머리 박힘 수정)

        Z3Armory armory;
        int index = -1;
        Vector3 half = new Vector3(0.7f, 0.65f, 0.7f);
        bool wasLocked;

        public int Index => index;
        public void Bind(Z3Armory owner, int i) { armory = owner; index = i; }

        public override bool CanThrow => false;
        public override float CarrySpeedMultiplier => speedMultiplier;
        public override bool CarryAllowsJump => false;
        public override string DropLabel => "내려놓기";
        public override bool Locked => armory != null && armory.SlotOf(this) >= 0;
        public override bool AllowPickUp(PlayerRole role) => !Locked;

        protected override void Awake()
        {
            base.Awake();
            var box = GetComponent<BoxCollider>();
            if (box != null) half = Vector3.Scale(box.size, transform.lossyScale) * 0.5f;
        }

        protected override Vector3 ClosestPoint(Vector3 from)
        {
            // 큰 상자: 가운데가 아니라 겉면까지 거리로 줍는다
            var b = new Bounds(transform.position, half * 2f);
            return b.ClosestPoint(from);
        }

        public override Vector3 PromptPoint => transform.position + Vector3.up * (half.y + 0.3f);

        static Vector3 Flat(Transform t)
        {
            Vector3 f = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            return f.sqrMagnitude > 0.0001f ? f.normalized : Vector3.forward;
        }

        static float BodyRadius(PlayerController p)
        {
            var cc = p.GetComponent<CharacterController>();
            return cc != null ? cc.radius : 0.35f;
        }

        protected override void HoldPose(PlayerController holder, out Vector3 position, out Quaternion rotation)
        {
            Vector3 fwd = Flat(holder.transform);
            rotation = Quaternion.LookRotation(fwd);
            // 두 손 사이에 끼워 든다 (상자 들기 동작을 따라 움직임). 줍는 중 손이 닿기 전에는 제자리
            Transform l = holder.LeftHandBone, r = holder.RightHandBone;
            if (l != null && r != null)
            {
                if (!holder.HandReachedItem) { position = transform.position; rotation = transform.rotation; return; }
                // 두 손이 몸 한쪽으로 치우친 동작이라, 높이·앞뒤만 손을 따르고 좌우는 몸 가운데에 둔다
                Vector3 feet = holder.transform.position;
                Vector3 mid = (l.position + r.position) * 0.5f - feet;
                Vector3 right = Vector3.Cross(Vector3.up, fwd);
                position = feet + Vector3.up * (mid.y + handOffset.y) + fwd * (Vector3.Dot(mid, fwd) + handOffset.z) + right * handOffset.x;
                return;
            }
            position = holder.transform.position + Vector3.up * (holdHeight + half.y) + fwd * (BodyRadius(holder) + holdGap + half.z);
        }

        // 몸 앞 바닥에 똑바로 놓는다
        public override void AdjustPutDown(PlayerController holder, ref Vector3 origin)
        {
            Vector3 fwd = Flat(holder.transform);
            origin = holder.transform.position + fwd * (BodyRadius(holder) + holdGap + half.z) + Vector3.up * (half.y + 0.05f);
            if (Physics.Raycast(origin + Vector3.up * 0.5f, Vector3.down, out var g, half.y + 2f, ~0, QueryTriggerInteraction.Ignore)
                && !g.collider.transform.IsChildOf(transform) && g.collider.GetComponent<CharacterController>() == null)
                origin.y = g.point.y + half.y + 0.02f;
        }

        protected override Vector3 ThrowSpin(Vector3 velocity) => Vector3.zero;

        protected override void OnThrown(Vector3 origin, Vector3 velocity)
        {
            base.OnThrown(origin, velocity);
            if (!HasAuthority) return;
            // 똑바로 세운다 (든 사람이 보던 방향)
            Vector3 f = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (f.sqrMagnitude > 0.0001f) { rb.rotation = Quaternion.LookRotation(f); transform.rotation = rb.rotation; }
            if (armory != null) armory.TryPlace(this, origin);
        }

        /// <summary>칸에 들어갔거나 리셋됐을 때 물리·자리를 다시 맞춘다 (Z3Armory가 부름)</summary>
        public void RefreshLock()
        {
            ApplyPhysics();
            SnapToSlot();
        }

        void SnapToSlot()
        {
            if (armory == null) return;
            int slot = armory.SlotOf(this);
            if (slot < 0 || !armory.SlotPose(slot, out var p, out var r)) return;
            if (rb != null && !rb.isKinematic) rb.linearVelocity = rb.angularVelocity = Vector3.zero;
            if (rb != null) { rb.position = p; rb.rotation = r; }
            transform.SetPositionAndRotation(p, r);
        }

        protected override void LateUpdate()
        {
            bool locked = Locked;
            if (locked != wasLocked) { wasLocked = locked; ApplyPhysics(); }
            if (locked && Holder == PlayerRole.None) { SnapToSlot(); return; }
            base.LateUpdate();
        }
    }
}
