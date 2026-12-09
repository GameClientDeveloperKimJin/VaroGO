using System.Collections.Generic;
using UnityEngine;

namespace VaroGO.Client
{
    // Stage2 Z7 굴러오는 물건 하나 (바위·항아리·통·석상 조각·부러진 기둥·쇠붙이). DebrisCourse가 켜고 끈다.
    // 판정 주인 PC만 물리로 굴리고(중력·마찰·튀는 물리 재질), 다른 PC는 NetworkTransform 위치를 그대로 그린다.
    // 맞으면 기절 (사용자 결정 2026-12-04, 이전: 넉백). 기절 중 또 맞으면 그 사람만 체크포인트로. 색과 상관없이 둘 다 맞는다(보이는 것만 각자 색).
    // 맞으면 넉백 (사용자 결정 2026-12-02: 시제품대로 — 2026-12-04 기절로 바뀜, 아래 넉백 값은 쓰지 않는다). 모든 물건은 엎드린 사람을 뛰어넘는다 (5단계 평가 1회차 사용자 결정: 엎드리기가 주된 회피).
    // 공중에 뜬 동안은 떨어질 자리에 롤러 모양 유령과 바닥 그림자를 보여 준다 (모든 PC가 같은 계산. 2026-12-04 2차 피드백: 원판 대신).
    // 출처: 기획자 시제품 Assets/Stage2_Z7/Z7Debris.cs (2026-12-02).
    [RequireComponent(typeof(Rigidbody))]
    public class RollingDebris : MonoBehaviour
    {
        [Tooltip("겉모습 묶음 (레드만/블루만 보이는 물건은 여기에 MagicVisibility)")]
        [SerializeField] GameObject visual;
        [Tooltip("굴러갈 때 물리 재질 (종류별: 마찰·튕김). 튀는 물건은 아래 Bouncy Material")]
        [SerializeField] PhysicsMaterial rollingMaterial;
        [SerializeField] PhysicsMaterial bouncyMaterial;
        [Tooltip("이 빠르기(m/s)보다 느리면 맞아도 넉백하지 않는다")]
        [SerializeField] float minHitSpeed = 3.5f; // 평가 3회차: 모양대로 충돌 뒤 느리게 구르는 물건(2~3m/s)에도 세게 튕겨 3.5로
        [Tooltip("맞았다고 보는 거리: 물건 표면에서 캐릭터 가슴까지 (m)")]
        [SerializeField] float hitDistance = 0.55f;
        [Tooltip("넉백 수평 빠르기 = 물건 빠르기 × 이 값 (최소·최대로 자름)")]
        [SerializeField] float knockScale = 1.4f;
        [SerializeField] float knockMin = 5f, knockMax = 16f;
        [SerializeField] float knockUp = 4f;
        [Tooltip("물건이 엎드린 사람 앞 이 거리(m)에서 뛰어오른다 (판정 주인 PC)")]
        [SerializeField] float hopAheadDistance = 3f;
        [SerializeField] float hopUpSpeed = 6f;
        [Tooltip("뛰어오르는 빠르기에 크기(m)마다 더하는 값 (큰 물건이 더 높이 넘는다)")]
        [SerializeField] float hopUpPerSize = 1.6f;
        [Tooltip("모양대로 만든 충돌체 (비우면 이 오브젝트의 모든 충돌체). 크기 기준인 원래 구·캡슐은 꺼 둔다")]
        [SerializeField] Collider[] shapeColliders = new Collider[0];
        [Tooltip("이 시간(초) 동안 거의 안 움직이면 사라진다 (둥글지 않은 물건이 통로를 막지 않게)")]
        [SerializeField] float stuckSeconds = 2.5f;

        const float MaxRealSpeed = 40f; // 이보다 빠르면 순간이동으로 본다 (실제 롤러는 15m/s 안쪽)
        Rigidbody body;
        Collider[] colliders;
        Vector3 home;
        Quaternion homeRot;
        float born, lastHopAt;
        bool active, hop;
        Vector3 lastPos, velocity;
        readonly Dictionary<PlayerController, float> hits = new Dictionary<PlayerController, float>();

        public bool Active => active;

        // 굴러가는 소리: 실제로 빠르게 움직이는 동안만 (그 자리 3D 루프). 느려지거나 꺼지면 서서히 멈춘다
        GameAudio.AudioLoop rollLoop;
        void UpdateRollSound()
        {
            float speed = velocity.magnitude;
            bool on = active && speed > 2f;
            if (on)
            {
                float vol = Mathf.Clamp(0.25f + speed * 0.04f + transform.localScale.x * 0.1f, 0.25f, 0.85f);
                if (rollLoop == null || !rollLoop.IsPlaying)
                    rollLoop = GameAudio.Loop("sfx_s2_spiked_roller_roll", AudioKind.Sfx, vol, 0.25f, true, () => this != null ? transform.position : Vector3.zero, 3f, 30f);
                rollLoop?.SetVolume(vol);
            }
            else if (rollLoop != null) { rollLoop.Stop(0.3f); rollLoop = null; }
        }

        void OnDisable() { rollLoop?.Stop(0.1f); rollLoop = null; }

        void Awake()
        {
            body = GetComponent<Rigidbody>();
            colliders = shapeColliders != null && shapeColliders.Length > 0 ? shapeColliders : GetComponents<Collider>();
            home = transform.position;
            homeRot = transform.rotation;
            lastPos = transform.position;
        }

        // 모든 PC: 공유 상태대로 보이기·충돌·물리 주인을 맞춘다
        public void ApplyState(bool on, float size, bool hopping, bool authority)
        {
            if (on != active && !on) { hits.Clear(); }
            active = on;
            hop = hopping;
            if (visual && visual.activeSelf != on) visual.SetActive(on);
            foreach (var c in colliders) if (c.enabled != on) c.enabled = on;
            bool kinematic = !authority || !on;
            if (body.isKinematic != kinematic) body.isKinematic = kinematic;
            if (on && Mathf.Abs(transform.localScale.x - size) > 0.001f) transform.localScale = Vector3.one * size;
            if (!on && authority && (transform.position - home).sqrMagnitude > 0.01f) transform.SetPositionAndRotation(home, homeRot);
        }

        // 판정 주인 PC: 경사 위에 가만히 놓는다. 이후 움직임은 중력과 마찰이 만든다 (시제품과 같음)
        public void AuthorityLaunch(Vector3 position, float size, bool hopping, float sideSpeed = 0f)
        {
            born = Time.time;
            slowSince = -1f;
            hits.Clear();
            transform.localScale = Vector3.one * size;
            body.isKinematic = false;
            body.useGravity = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.linearDamping = 0.015f;
            body.angularDamping = 0.025f;
            body.maxAngularVelocity = 30f;
            body.mass = 35f * size * size * size;
            foreach (var c in colliders) c.sharedMaterial = hopping ? bouncyMaterial : rollingMaterial;
            if (visual) visual.transform.localRotation = Quaternion.identity;
            body.position = position;
            body.rotation = Quaternion.Euler(0f, 0f, 90f);
            transform.SetPositionAndRotation(position, body.rotation);
            body.linearVelocity = new Vector3(sideSpeed, 0f, 0f); // 비스듬히 굴러오는 물건은 옆 속도를 갖고 출발
            body.angularVelocity = Vector3.zero;
            body.WakeUp();
            lastPos = position;
        }

        float slowSince = -1f;
        public bool ShouldDespawn(float minZ)
        {
            // 판정 주인만 부른다: 거의 멈춘 채 오래 있으면 사라짐
            if (Time.time - born > 2f && velocity.sqrMagnitude < 0.16f) { if (slowSince < 0f) slowSince = Time.time; }
            else slowSince = -1f;
            bool stuck = slowSince >= 0f && Time.time - slowSince > stuckSeconds;
            return stuck || transform.position.z < minZ || transform.position.y < 0f || Mathf.Abs(transform.position.x) > 22f || Time.time - born > 28f;
        }

        void FixedUpdate()
        {
            // 모든 PC에서 같은 방식으로 빠르기를 구한다 (주인이 아니면 Rigidbody 속도가 없다)
            var p = transform.position;
            velocity = (p - lastPos) / Mathf.Max(Time.fixedDeltaTime, 0.0001f);
            lastPos = p;
            // 순간이동(제자리로 돌아감·출발 자리로 옮김, 상대 PC는 NetworkTransform이 한 번에 옮김)은 빠르기가 아니다.
            // 2026-12-04 온라인 회귀: 클론에서 166m/s로 계산돼 굴러오지도 않은 롤러에 기절함 (이전 넉백 이상값 119.5와 같은 원인)
            if (velocity.sqrMagnitude > MaxRealSpeed * MaxRealSpeed) velocity = Vector3.zero;
            UpdateRollSound();
            if (!active) return;
            IgnorePlayers();
            if (!body.isKinematic) HopOverProne();
            HitLocalPlayers();
        }

        // ---- 떨어질 자리 표시 ----
        Transform landingMarker;
        public void SetLandingMarker(Transform m) { landingMarker = m; }

        /// <summary>롤러 유령 배치: 바닥 점·법선, 롤러 축, 크기(지름). 유령의 로컬 X = 롤러 축, 로컬 Y = 바닥 법선.
        /// 깜빡이지 않는다 (2026-12-05 피드백: 투명도 깜빡임 제거)</summary>
        public static void PlaceGhost(Transform marker, Vector3 ground, Vector3 normal, Vector3 axis, float size)
        {
            axis = Vector3.ProjectOnPlane(axis, normal);
            if (axis.sqrMagnitude < 0.0001f) axis = Vector3.ProjectOnPlane(Vector3.right, normal);
            axis.Normalize();
            marker.SetPositionAndRotation(ground + normal * 0.03f, Quaternion.LookRotation(Vector3.Cross(axis, normal), normal));
            marker.localScale = Vector3.one * size;
        }

        // 표시가 켜졌다 꺼졌다 하지 않게: 짧은 튐(공중 0.25초 미만)에는 켜지 않고,
        // 켜진 뒤 예측이 잠깐 끊겨도(경사 요철·원격 빠르기 흔들림) 0.2초는 마지막 자리에 둔다
        const float MarkerMinAir = 0.25f, MarkerHold = 0.2f;
        float markerSeenAt = float.NegativeInfinity;

        void Update()
        {
            if (landingMarker == null) return;
            bool on = landingMarker.gameObject.activeSelf;
            bool show = false;
            if (active)
            {
                if (TryPredictLanding(out var point, out var normal, out float t) && t > (on ? 0.08f : MarkerMinAir))
                {
                    show = true;
                    markerSeenAt = Time.time;
                    PlaceGhost(landingMarker, point, normal, transform.up, transform.localScale.x); // 롤러 축 = 원기둥 충돌체의 로컬 Y
                }
                else if (on && Time.time - markerSeenAt < MarkerHold) show = true;
            }
            if (on != show) landingMarker.gameObject.SetActive(show);
        }

        // 공중이면 지금 빠르기와 중력으로 떨어질 자리를 구한다 (바닥에 닿아 있으면 false)
        bool TryPredictLanding(out Vector3 point, out Vector3 normal, out float time)
        {
            point = normal = Vector3.zero; time = 0f;
            float r = transform.localScale.x * 0.5f;
            var c = transform.position;
            if (Physics.Raycast(c, Vector3.down, r + 0.35f, ~0, QueryTriggerInteraction.Ignore)) return false;
            var v = velocity; var g = Physics.gravity;
            var prev = c - Vector3.up * r;
            const float dt = 0.04f;
            for (float tt = dt; tt < 2.5f; tt += dt)
            {
                var next = c + v * tt + 0.5f * g * tt * tt - Vector3.up * r;
                if (Physics.Linecast(prev, next, out var hit, ~0, QueryTriggerInteraction.Ignore) && hit.collider.attachedRigidbody != body && hit.collider.GetComponentInParent<PlayerController>() == null)
                { point = hit.point; normal = hit.normal; time = tt; return true; }
                prev = next;
            }
            return false;
        }

        // 캐릭터와는 물리로 부딪히지 않는다 (맞음은 HitLocalPlayers가 거리로 판정). 기절해 쓰러진 사람에 막혀 멈추지 않고 지나간다
        readonly HashSet<Collider> ignored = new HashSet<Collider>();
        void IgnorePlayers()
        {
            foreach (var pl in PlayerController.All)
            {
                if (pl == null) continue;
                var cc = pl.GetComponent<CharacterController>();
                if (cc == null || ignored.Contains(cc)) continue;
                ignored.Add(cc);
                foreach (var c in colliders) if (c != null) Physics.IgnoreCollision(c, cc, true);
            }
        }

        // 앞에 엎드린 사람이 있으면 뛰어올라 넘어간다 (모든 물건)
        void HopOverProne()
        {
            if (Time.time - lastHopAt < 1f) return;
            var v = body.linearVelocity; var flat = new Vector3(v.x, 0f, v.z);
            if (flat.sqrMagnitude < 1f || Mathf.Abs(v.y) > 1.5f) return;
            foreach (var pl in PlayerController.All)
            {
                if (pl == null || pl.IsDead || !pl.IsProne) continue;
                var to = pl.transform.position - transform.position; to.y = 0f;
                if (to.magnitude < hopAheadDistance + transform.localScale.x && Vector3.Dot(to.normalized, flat.normalized) > 0.6f)
                {
                    body.linearVelocity = new Vector3(v.x, hopUpSpeed + hopUpPerSize * transform.localScale.x, v.z);
                    lastHopAt = Time.time;
                    return;
                }
            }
        }

        // 각 PC가 자기 캐릭터만 판정한다
        void HitLocalPlayers()
        {
            float speed = velocity.magnitude;
            if (speed <= minHitSpeed) return;
            foreach (var pl in PlayerController.All)
            {
                if (pl == null || !pl.IsLocal || pl.IsDead || pl.IsSeated) continue;
                bool wasStunned = pl.IsStunned;
                if (pl.IsProne) continue; // 엎드리면 모든 물건이 넘어간다
                if (hits.TryGetValue(pl, out float t) && Time.time - t < 1f) continue;
                Vector3 chest = pl.transform.position + Vector3.up * 0.9f;
                Vector3 point = colliders.Length > 0 ? colliders[0].ClosestPoint(chest) : transform.position;
                if (Vector3.Distance(chest, point) > hitDistance) continue;
                Vector3 flat = new Vector3(velocity.x, 0f, velocity.z);
                // 기절해 쓰러진 사람은 방향 상관없이 맞는다 (롤러가 지나가는 중)
                if (!wasStunned && Vector3.Dot(flat, chest - transform.position) <= 0f) continue;
                int result = pl.RollerHit();
                if (result == 0) continue;
                hits[pl] = Time.time;
                GameAudio.PlayAt("sfx_s2_debris_giant", chest, 0.8f, 1f, null, 5f, 45f); // 쾅 (맞은 PC에서)
                // 내 눈에 안 보이는 물건이면 맞은 순간 잠깐 보여 준다
                if (visual) { var mv = visual.GetComponent<MagicVisibility>(); if (mv) mv.Flash(0.8f); }
                Debug.Log($"[Z7] {name} → {pl.Role} {(result == 1 ? "기절" : "기절 중 또 맞음 → 체크포인트")} (빠르기 {speed:F1})");
            }
        }
    }
}
