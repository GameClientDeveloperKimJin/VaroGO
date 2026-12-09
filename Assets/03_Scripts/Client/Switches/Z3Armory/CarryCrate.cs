using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// Stage2 Z3 들어 나르는 상자 (2026-12-09). E 줍기 / G 내려놓기. 던질 수 없고, 든 동안 느려지고 점프할 수 없다.
    /// 받침대 앞 구역(Z3Armory)에서는 미리보기 자리에 G로 놓고, 놓인 상자는 물리로 안 밀린다.
    /// 다시 들 수 있지만 위에 다른 상자가 얹혀 있으면 못 든다.
    /// 바닥에 있을 때 위치는 돌과 같이 권한 PC의 물리 + NetworkTransform.
    /// </summary>
    public class CarryCrate : CarryItem
    {
        [Tooltip("든 동안 걷기 빠르기 배율")]
        [SerializeField] float speedMultiplier = 0.4f; // 2026-12-10 팀 테스트: 0.7 → 0.4
        [Tooltip("든 자세: 상자 밑면이 발보다 이만큼 위 (m)")]
        [SerializeField] float holdHeight = 0.45f;
        [Tooltip("든 자세: 몸 겉면과 상자 앞쪽 면 사이 (m)")]
        [SerializeField] float holdGap = 0.13f; // 2026-12-10 Fable 검수: 내려놓을 때 코가 상자에 닿지 않게 0.1 → 0.13
        [Tooltip("두 손으로 밑을 받쳐 들기: x = 좌우(+오른쪽), y = 두 손목 가운데에서 상자 밑면까지 위, z = 손목에서 상자 몸 쪽 면까지 뒤(+면 손목보다 몸 쪽). 손 뼈가 없으면 위 두 값으로 몸 앞")]
        [SerializeField] Vector3 handOffset = new Vector3(0f, 0.02f, 0.05f); // 2026-12-10 로드맵 21번: 밑을 받쳐 들기 (CarryBoxArmBake)

        [Tooltip("상자 몸 쪽 면이 몸 가운데에서 최소 이만큼 앞 (m). 줍기 동작 중 상자가 몸을 덮지 않게")]
        [SerializeField] float bodyClear = 0.3f;
        [Tooltip("상자 몸 쪽 면이 가슴 뼈에서 최소 이만큼 앞 (m). 달릴 때 상체를 숙여도 얼굴이 상자에 닿지 않게")]
        [SerializeField] float chestClear = 0.28f;

        [SerializeField] string blockedMessage = "위에 상자가 있어 들 수 없습니다";

        Z3Armory armory;
        int index = -1;
        Vector3 half = new Vector3(0.56f, 0.65f, 0.56f);
        bool wasPlaced;

        public int Index => index;
        /// <summary>상자 크기의 절반 (월드, m)</summary>
        public Vector3 HalfSize => half;
        public void Bind(Z3Armory owner, int i) { armory = owner; index = i; }

        public override bool CanThrow => false;
        // 2026-12-10: 키 큰 상자에 숙이는 줍기 동작을 쓰면 머리가 상자를 뚫는다 → 숙이지 않고 들어 올린다 (겉모습은 아래 BlendVisual이 부드럽게 옮김)
        public override bool BendToPickUp => false;
        public override float CarrySpeedMultiplier => speedMultiplier;
        public override bool CarryAllowsJump => false;
        public override string DropLabel => "내려놓기";
        bool Placed => armory != null && armory.IsPlaced(this);
        protected override bool Frozen => Placed; // 놓인 상자는 권한 PC에서도 물리를 멈춘다
        public override bool AllowPickUp(PlayerRole role) => !HasCrateOnTop();

        public override bool CanPickUp(PlayerController who, out string reason)
        {
            reason = null;
            if (HasCrateOnTop()) { reason = blockedMessage; return false; }
            return true;
        }

        // 윗면 바로 위에 다른 상자가 얹혀 있나
        static readonly Collider[] topHits = new Collider[16];
        bool HasCrateOnTop()
        {
            Vector3 center = transform.position + Vector3.up * (half.y + 0.1f);
            int n = Physics.OverlapBoxNonAlloc(center, new Vector3(half.x * 0.9f, 0.08f, half.z * 0.9f), topHits, transform.rotation, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = topHits[i] != null ? topHits[i].GetComponentInParent<CarryCrate>() : null;
                if (c != null && c != this) return true;
            }
            return false;
        }

        // ---------- G 놓기 (받침대 앞 구역) ----------
        public override bool CanPutDown(PlayerController holder, out string reason)
        {
            reason = null;
            if (armory != null && armory.PreviewPose(holder, this, out _, out _, out bool valid) && !valid)
            {
                reason = armory.CannotPlaceMessage;
                return false;
            }
            return true;
        }

        public override bool PutDownPose(PlayerController holder, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            return armory != null && armory.PreviewPose(holder, this, out position, out rotation, out bool valid) && valid;
        }

        public override void OnPutDownAt(PlayerController holder, Vector3 position, Quaternion rotation)
        {
            if (armory != null) armory.RequestPlace(this, position, rotation);
        }

        protected override void OnHolderChanged()
        {
            base.OnHolderChanged();
            // 권한 PC: 놓인 상자를 누가 들면 놓임을 푼다
            if (armory != null && HasAuthority && Holder != PlayerRole.None && armory.IsPlaced(this)) armory.Lift(this);
        }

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
                // 두 손바닥 위에 상자 밑면, 몸 쪽 면은 손목보다 handOffset.z 뒤 (손바닥이 밑면 아래에 들어감)
                // 줍기 동작 중(손이 몸 가까이 낮게 올라옴)에도 상자가 몸을 덮지 않게 몸 쪽 면은 몸 가운데에서 bodyClear 앞까지만
                float ahead = Mathf.Max(Vector3.Dot(mid, fwd) - handOffset.z, bodyClear) + half.z;
                // 달리기처럼 상체를 숙이면 머리가 앞으로 나온다 → 가슴 뼈보다 chestClear 앞까지 민다 (2026-12-10 Fable 검수)
                Transform chest = holder.BackBone;
                if (chest != null) ahead = Mathf.Max(ahead, Vector3.Dot(chest.position - feet, fwd) + chestClear + half.z);
                position = feet + Vector3.up * (mid.y + handOffset.y + half.y) + fwd * ahead + right * handOffset.x;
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
            SnapToPlaced(); // 놓기 요청이 먼저 왔으면 그 자세로 (늦게 오면 RefreshLock이 맞춘다)
        }

        /// <summary>놓였거나 풀렸을 때 물리·자리를 다시 맞춘다 (Z3Armory가 부름)</summary>
        public void RefreshLock()
        {
            ApplyPhysics();
            if (Holder == PlayerRole.None) SnapToPlaced();
        }

        void SnapToPlaced()
        {
            if (armory == null || !armory.PlacedPose(this, out var p, out var r)) return;
            if (rb != null && !rb.isKinematic) rb.linearVelocity = rb.angularVelocity = Vector3.zero;
            if (rb != null) { rb.position = p; rb.rotation = r; }
            transform.SetPositionAndRotation(p, r);
        }

        protected override void LateUpdate()
        {
            bool placed = Placed;
            if (placed != wasPlaced) { wasPlaced = placed; ApplyPhysics(); }
            if (placed && Holder == PlayerRole.None) SnapToPlaced();
            else base.LateUpdate();
            BlendVisual();
        }

        // ---------- 겉모습 부드럽게 옮기기 (2026-12-10) ----------
        // 숙이지 않고 줍고 놓으므로 상자 자리가 한 프레임에 크게 바뀐다(바닥 ↔ 손). 판정은 바로 옮기고, 겉모습(Visual)만 짧게 따라간다
        [Tooltip("줍기·놓기 때 상자 겉모습이 새 자리로 옮겨 가는 시간 (초)")]
        [SerializeField] float visualBlendTime = 0.25f;
        const float JumpDistance = 0.3f; // 한 프레임에 이보다 많이 움직이면 부드럽게 옮긴다
        Transform visual;
        Vector3 visualRestPos, lastRestPos, blendFromPos, lastShownPos;
        Quaternion visualRestRot = Quaternion.identity, blendFromRot = Quaternion.identity, lastShownRot = Quaternion.identity;
        bool visualReady, hasLastRest;
        PlayerRole lastHolder;
        float blendStart = float.NegativeInfinity;

        void BlendVisual()
        {
            if (!visualReady)
            {
                visualReady = true;
                visual = transform.Find("Visual");
                if (visual != null) { visualRestPos = visual.localPosition; visualRestRot = visual.localRotation; }
            }
            if (visual == null) return;
            Vector3 restPos = transform.TransformPoint(visualRestPos);
            Quaternion restRot = transform.rotation * visualRestRot;
            // 상대 화면에서는 놓인 상자가 프레임마다 조금씩(0.3m 미만) 내려와 거리로는 못 잡는다 → 든 사람이 바뀐 순간도 옮기기 시작 (2026-12-10 3-B 온라인 시험)
            var holderNow = Holder;
            bool holderChanged = hasLastRest && holderNow != lastHolder;
            lastHolder = holderNow;
            if (hasLastRest && (holderChanged || (restPos - lastRestPos).sqrMagnitude > JumpDistance * JumpDistance))
            {
                blendFromPos = lastShownPos; // 지난 프레임에 보이던 자리에서 출발 (옮기는 중에 또 바뀌어도 끊기지 않게)
                blendFromRot = lastShownRot;
                blendStart = Time.time;
            }
            lastRestPos = restPos;
            hasLastRest = true;
            float t = visualBlendTime > 0f ? (Time.time - blendStart) / visualBlendTime : 1f;
            if (t >= 1f)
            {
                visual.localPosition = visualRestPos;
                visual.localRotation = visualRestRot;
            }
            else
            {
                float k = Mathf.SmoothStep(0f, 1f, t);
                visual.SetPositionAndRotation(Vector3.Lerp(blendFromPos, restPos, k), Quaternion.Slerp(blendFromRot, restRot, k));
            }
            lastShownPos = visual.position;
            lastShownRot = visual.rotation;
        }
    }
}
