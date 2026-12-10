using System.Collections.Generic;
using UnityEngine;

namespace VaroGO.Client
{
    // Stage2 Z7 굴러오는 물건 하나 (바위·항아리·통·석상 조각·부러진 기둥·쇠붙이). DebrisCourse가 켜고 끈다.
    // 판정 주인 PC만 물리로 굴리고(중력·마찰·튀는 물리 재질), 다른 PC는 NetworkTransform 위치를 그대로 그린다.
    // 맞으면 기절 (사용자 결정 2026-12-04, 이전: 넉백). 기절 중 또 맞으면 그 사람만 체크포인트로. 색과 상관없이 둘 다 맞는다(보이는 것만 각자 색).
    // 맞으면 넉백 (사용자 결정 2026-12-02: 시제품대로 — 2026-12-04 기절로 바뀜, 아래 넉백 값은 쓰지 않는다).
    // 2026-12-11 사용자 결정: 롤러는 턱에서만 튀고 나머지는 물리대로 구른다. 엎드린 사람을 뛰어넘는 동작·엎드림 무적은 없앴다 (엎드리기는 턱에서 튄 롤러 밑으로 피할 때만 쓸모).
    // 공중에 뜬 동안은 떨어질 자리에 롤러 모양 유령과 바닥 그림자를 보여 준다 (모든 PC가 같은 계산. 2026-12-04 2차 피드백: 원판 대신).
    // 2026-12-10 팀 테스트: 오르막 가로 턱(DebrisCourse.ridgeZ)에서 판정 주인 PC가 위로 튀게 한다 (턱 충돌체와는 부딪히지 않음).
    // 2026-12-09 빌드 테스트 피드백: 맞음 판정을 캐릭터 몸통(캡슐)과 물건 겉면 사이 거리로 바꾸고, 지나간 길도 검사한다.
    // 빠르기는 위치가 실제로 바뀐 순간으로 구한다 (방장이 아닌 PC는 위치가 네트워크 틱마다만 바뀐다).
    // 출처: 기획자 시제품 Assets/Stage2_Z7/Z7Debris.cs (2026-12-02).
    [RequireComponent(typeof(Rigidbody))]
    public class RollingDebris : MonoBehaviour
    {
        [Tooltip("겉모습 묶음 (켜고 끌 때 이 오브젝트를 켜고 끈다)")]
        [SerializeField] GameObject visual;
        [Tooltip("굴러갈 때 물리 재질 (종류별: 마찰·튕김). 튀는 물건은 아래 Bouncy Material")]
        [SerializeField] PhysicsMaterial rollingMaterial;
        [SerializeField] PhysicsMaterial bouncyMaterial;
        [Tooltip("이 빠르기(m/s)보다 느리면 맞아도 넉백하지 않는다")]
        [SerializeField] float minHitSpeed = 3.5f; // 평가 3회차: 모양대로 충돌 뒤 느리게 구르는 물건(2~3m/s)에도 세게 튕겨 3.5로
        [Tooltip("맞음 여유: 물건 겉면과 캐릭터 몸통 사이가 이 거리(m) 안이면 맞는다")]
        [SerializeField] float hitMarginBase = 0.08f;
        [Tooltip("맞음 여유에 물건 크기(m)마다 더하는 값 (큰 물건일수록 조금 넉넉하게)")]
        [SerializeField] float hitMarginPerSize = 0.04f;
        [Tooltip("맞음 판정 겉면을 크기(m)마다 이만큼 안쪽으로 들인다. 충돌 원기둥은 가시 끝까지 꽉 차 있어(크기 1 기준 반지름 0.5, 드럼 몸통 약 0.38)\n가시 사이 빈 곳에 닿아도 맞았다 (2026-12-11 사용자 지적). 0.12면 여유를 더해 가시 중간 깊이(크기 3.5에서 축에서 약 1.55m)에 몸이 닿아야 맞는다")]
        [SerializeField] float hitInsetPerSize = 0.12f;
        [Tooltip("넉백 수평 빠르기 = 물건 빠르기 × 이 값 (최소·최대로 자름)")]
        [SerializeField] float knockScale = 1.4f;
        [SerializeField] float knockMin = 5f, knockMax = 16f;
        [SerializeField] float knockUp = 4f;
        [Tooltip("모양대로 만든 충돌체 (비우면 이 오브젝트의 모든 충돌체). 크기 기준인 원래 구·캡슐은 꺼 둔다")]
        [SerializeField] Collider[] shapeColliders = new Collider[0];
        [Tooltip("굴러가는 빠르기가 목표보다 느릴 때 비탈 아래로 미는 세기 (m/s², 판정 주인 PC)")]
        [SerializeField] float rollAccel = 8f;
        [Tooltip("이 시간(초) 동안 거의 안 움직이면 사라진다 (둥글지 않은 물건이 통로를 막지 않게)")]
        [SerializeField] float stuckSeconds = 2.5f;

        const float MaxRealSpeed = 40f; // 이보다 빠르면 순간이동으로 본다 (실제 롤러는 15m/s 안쪽)
        // 크기 1일 때 롤러 축(로컬 Y) 길이: Roller_Collider 원기둥 높이 2 × 0.9. 유령(Ghost_Mesh·Footprint)도 같은 비율
        public const float LengthAtScale1 = 1.8f;
        float axisLength;       // 롤러 가로 길이 (m). 0이면 굵기와 같은 비율 (DebrisCourse가 알려 준다, 2026-12-11)

        /// <summary>롤러 가로 길이를 굵기와 따로 정한다 (0 = 같은 비율). 모든 PC가 같은 값 (씬 값)</summary>
        public void SetLength(float length, float mass = 0f) { axisLength = Mathf.Max(0f, length); fixedMass = Mathf.Max(0f, mass); }
        float fixedMass;        // 롤러 무게 (kg). 0이면 크기로 계산 (2026-12-11)
        Vector3 ScaleFor(float size) => axisLength > 0f ? new Vector3(size, axisLength / LengthAtScale1, size) : Vector3.one * size;
        Rigidbody body;
        Collider[] colliders;
        Vector3 home;
        Quaternion homeRot;
        float born;
        bool active, hop;
        bool leftHome;          // 방장이 아닌 PC: 켜진 뒤 위치가 보관 자리를 벗어났는가
        Vector3 lastPos, velocity;
        float lastMoveAt;
        Vector3 lastHitPos;     // 지난 판정 때 위치 (지나간 길 검사)
        bool hasLastHitPos;
        // 오르막 아래 낭떠러지 (DebrisCourse가 알려 준다, 월드 z 범위). 이 위에 오면 곧장 떨어진다
        float pitMin = float.NegativeInfinity, pitMax = float.NegativeInfinity;
        bool dropping;          // 판정 주인 PC: 낭떠러지로 떨어지는 중 (충돌 꺼짐)

        Vector3 downhill = new Vector3(0f, -0.2f, -1f).normalized; // 비탈 아래 방향
        float cruise;           // 판정 주인 PC: 이 빠르기(m/s)까지 비탈 아래로 밀어 준다 (0 = 안 밂)

        public void SetCourse(float pitZMin, float pitZMax, Vector3 downhillDirection)
        {
            pitMin = pitZMin; pitMax = pitZMax;
            if (downhillDirection.sqrMagnitude > 0.0001f) downhill = downhillDirection.normalized;
        }
        // 오르막 가로 턱 (2026-12-10 팀 테스트): 앞면이 턱 z에 닿으면 턱마다 한 번 위로 튄다 (판정 주인 PC)
        float[] ridgeZ = new float[0];
        Collider[] ridgeColliders = new Collider[0];
        float ridgeHopSpeed;
        int ridgesPassed;       // 이번 출발에서 이미 튄 턱 (비트)
        bool ridgesIgnored;     // 이번 출발에서 턱 충돌체와 부딪히지 않게 했는가 (충돌체를 껐다 켜면 풀린다)

        public void SetRidges(float[] zs, float hopHeight, Collider[] cols)
        {
            ridgeZ = zs ?? new float[0];
            ridgeColliders = cols ?? new Collider[0];
            ridgeHopSpeed = Mathf.Sqrt(2f * Mathf.Abs(Physics.gravity.y) * Mathf.Max(0f, hopHeight));
        }

        /// <summary>오르막 끝을 지나 낭떠러지 위에 있다 (모든 PC가 위치로 안다). 여기서는 맞지 않고 착지 표시도 없다</summary>
        bool OverPit => transform.position.z < pitMax - 0.1f;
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
            // 방장이 아닌 PC는 켜짐 신호가 위치보다 먼저 올 수 있다 → 보관 자리(꼭대기)를 벗어난 뒤에 보여 준다
            if (!on) { leftHome = false; dropping = false; }
            else if (!leftHome && (authority || (transform.position - home).sqrMagnitude > 0.25f)) leftHome = true;
            bool show = on && leftHome;
            if (show != active) { hits.Clear(); hasLastHitPos = false; }
            active = show;
            hop = hopping;
            if (visual && visual.activeSelf != show) visual.SetActive(show);
            bool solid = show && !dropping;
            foreach (var c in colliders) if (c.enabled != solid) c.enabled = solid;
            bool kinematic = !authority || !on;
            if (body.isKinematic != kinematic) body.isKinematic = kinematic;
            if (on && (transform.localScale - ScaleFor(size)).sqrMagnitude > 1e-6f) transform.localScale = ScaleFor(size);
            if (!on && authority && (transform.position - home).sqrMagnitude > 0.01f) transform.SetPositionAndRotation(home, homeRot);
        }

        // 판정 주인 PC: 경사 위에 놓고 출발 빠르기를 준다 (비탈 아래 방향 + 비스듬한 물건의 옆 빠르기). 이후는 중력과 마찰
        public void AuthorityLaunch(Vector3 position, float size, bool hopping, Vector3 startVelocity, float cruiseSpeed = 0f)
        {
            cruise = cruiseSpeed;
            ridgesPassed = 0;
            ridgesIgnored = false;
            born = Time.time;
            slowSince = -1f;
            dropping = false;
            hits.Clear();
            hasLastHitPos = false;
            transform.localScale = ScaleFor(size);
            body.isKinematic = false;
            body.useGravity = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.linearDamping = 0.015f;
            body.angularDamping = 0.025f;
            body.maxAngularVelocity = 30f;
            body.mass = fixedMass > 0f ? fixedMass : 35f * size * size * size;
            foreach (var c in colliders) c.sharedMaterial = hopping ? bouncyMaterial : rollingMaterial;
            if (visual) visual.transform.localRotation = Quaternion.identity;
            body.position = position;
            body.rotation = Quaternion.Euler(0f, 0f, 90f);
            transform.SetPositionAndRotation(position, body.rotation);
            body.linearVelocity = startVelocity;
            // 미끄러지지 않고 구르며 출발하게 빠르기에 맞는 회전을 같이 준다 (아래쪽 = -z로 구름 → 월드 -x 축 회전)
            float roll = Mathf.Min(body.maxAngularVelocity, -startVelocity.z / Mathf.Max(0.05f, size * 0.5f));
            body.angularVelocity = Vector3.left * Mathf.Max(0f, roll);
            body.WakeUp();
            lastPos = position;
            lastMoveAt = Time.time;
            velocity = Vector3.zero;
        }

        float slowSince = -1f;
        public bool ShouldDespawn(float minZ, float minY)
        {
            // 판정 주인만 부른다: 거의 멈춘 채 오래 있으면 사라짐
            if (Time.time - born > 2f && velocity.sqrMagnitude < 0.16f) { if (slowSince < 0f) slowSince = Time.time; }
            else slowSince = -1f;
            bool stuck = slowSince >= 0f && Time.time - slowSince > stuckSeconds;
            return stuck || transform.position.z < minZ || transform.position.y < minY || Mathf.Abs(transform.position.x) > 22f || Time.time - born > 28f;
        }

        void FixedUpdate()
        {
            if (!active) return;
            IgnorePlayers();
            if (body.isKinematic || dropping) return;
            if (TryBeginDrop()) return;
            KeepAxisAcross();
            IgnoreRidges();
            if (HopOverRidge()) return;
            KeepRolling();
        }

        // 판정 주인 PC: 길이를 따로 정한 롤러는 축(로컬 Y)을 늘 통로를 가로지르게(월드 X) 두고 그 축으로만 구르게 한다.
        // 2026-12-11 싱글 테스트: 8.4m 롤러가 벽·다른 롤러에 부딪혀 세로로 돌면(최대 87°) 3m 낭떠러지에 다리처럼 걸쳐 뒤 롤러가 줄줄이 막혔다
        void KeepAxisAcross()
        {
            if (axisLength <= 0f) return;
            var up = transform.up;
            var target = up.x >= 0f ? Vector3.right : Vector3.left;
            if (Vector3.Angle(up, target) > 0.05f) body.rotation = Quaternion.FromToRotation(up, target) * body.rotation;
            body.angularVelocity = target * Vector3.Dot(body.angularVelocity, target);
        }

        void IgnoreRidges()
        {
            if (ridgesIgnored) return;
            ridgesIgnored = true;
            foreach (var r in ridgeColliders)
                if (r != null) foreach (var c in colliders) if (c != null && c.enabled) Physics.IgnoreCollision(c, r, true);
        }

        // 판정 주인 PC: 앞면(비탈 아래쪽 = -z)이 턱에 닿으면 위로 튄다. 앞으로 가는 빠르기는 그대로.
        // 비탈을 따라 내려가던 세로 빠르기(약 -2m/s)에 더한다 → 비탈 바닥에서 가장 높이 뜬 높이가 ridgeHopHeight
        // (그냥 위로 6.6m/s를 주면 바닥이 내려가는 만큼 더 떠서 바닥 위 3.7m·17m 비행이었다)
        bool HopOverRidge()
        {
            float front = transform.position.z - transform.localScale.x * 0.5f;
            for (int i = 0; i < ridgeZ.Length && i < 31; i++)
            {
                int bit = 1 << i;
                if ((ridgesPassed & bit) != 0 || front > ridgeZ[i] || transform.position.z < ridgeZ[i]) continue;
                ridgesPassed |= bit;
                var v = body.linearVelocity;
                float along = Vector3.Dot(v, downhill) * downhill.y; // 비탈을 따라가는 세로 빠르기 (내려가면 음수)
                body.linearVelocity = new Vector3(v.x, Mathf.Max(v.y, along + ridgeHopSpeed), v.z);                return true;
            }
            return false;
        }

        // 판정 주인 PC: 바닥에 닿아 있고 목표 빠르기보다 느리면 비탈 아래로 민다.
        // 중력만으로는 모난 충돌체가 7m/s쯤에서 더 빨라지지 않았다 (2026-12-09 빌드 테스트: 더 빠르게)
        void KeepRolling()
        {
            if (cruise <= 0f || Vector3.Dot(body.linearVelocity, downhill) >= cruise) return;
            if (!Physics.Raycast(transform.position, Vector3.down, transform.localScale.x * 0.5f + 0.35f, ~0, QueryTriggerInteraction.Ignore)) return;
            body.AddForce(downhill * rollAccel, ForceMode.Acceleration);
        }

        // 판정 주인 PC: 낭떠러지 위에 몸이 다 들어오면 앞으로 가는 빠르기를 없애고 충돌을 꺼서 곧장 떨어뜨린다.
        // 그냥 두면 빠른 물건은 틈을 날아 넘고, 틈만큼 큰 물건(지름 3m)은 양쪽 모서리에 낀다
        bool TryBeginDrop()
        {
            if (float.IsNegativeInfinity(pitMax)) return false;
            float radius = transform.localScale.x * 0.5f;
            float line = pitMax - 0.1f - Mathf.Min(radius, (pitMax - pitMin) * 0.5f - 0.1f);
            if (transform.position.z > line) return false;
            dropping = true;
            foreach (var c in colliders) if (c != null) c.enabled = false;
            var v = body.linearVelocity;
            body.linearVelocity = new Vector3(v.x * 0.3f, Mathf.Min(v.y, -2f), 0f);
            return true;
        }

        const float VelocityHold = 0.15f; // 위치가 안 바뀌어도 이 시간(초)은 마지막 빠르기를 유지 (네트워크 틱 사이)

        // 모든 PC에서 같은 방식으로 빠르기를 구한다 (주인이 아니면 Rigidbody 속도가 없다).
        // 위치가 실제로 바뀐 프레임에만 '바뀐 거리 ÷ 지난 시간'으로 구한다: 방장이 아닌 PC는 위치가 네트워크 틱마다만 바뀌어,
        // 물리 걸음마다 구하면 0과 2배를 오갔다 (0인 걸음은 판정을 건너뛰고, 2배는 순간이동으로 버려졌다)
        void TrackVelocity()
        {
            var p = transform.position;
            float now = Time.time, dt = now - lastMoveAt;
            var d = p - lastPos;
            if (d.sqrMagnitude > 1e-8f)
            {
                // 순간이동(제자리로 돌아감·출발 자리로 옮김, 상대 PC는 NetworkTransform이 한 번에 옮김)은 빠르기가 아니다.
                // 2026-12-04 온라인 회귀: 클론에서 166m/s로 계산돼 굴러오지도 않은 롤러에 기절함
                bool jump = dt > 0.25f || d.magnitude > MaxRealSpeed * Mathf.Max(dt, 0.005f);
                velocity = jump || dt <= 0f ? Vector3.zero : d / dt;
                if (jump) hasLastHitPos = false;
                lastPos = p;
                lastMoveAt = now;
            }
            else if (dt > VelocityHold) velocity = Vector3.zero;
        }

        // ---- 떨어질 자리 표시 ----
        Transform landingMarker;
        public void SetLandingMarker(Transform m) { landingMarker = m; }

        /// <summary>롤러 유령 배치: 바닥 점·법선, 롤러 축, 크기(지름). 유령의 로컬 X = 롤러 축, 로컬 Y = 바닥 법선.
        /// 깜빡이지 않는다 (2026-12-05 피드백: 투명도 깜빡임 제거). length: 롤러 가로 길이 (0 = 굵기와 같은 비율)</summary>
        public static void PlaceGhost(Transform marker, Vector3 ground, Vector3 normal, Vector3 axis, float size, float length = 0f)
        {
            axis = Vector3.ProjectOnPlane(axis, normal);
            if (axis.sqrMagnitude < 0.0001f) axis = Vector3.ProjectOnPlane(Vector3.right, normal);
            axis.Normalize();
            marker.SetPositionAndRotation(ground + normal * 0.03f, Quaternion.LookRotation(Vector3.Cross(axis, normal), normal));
            marker.localScale = length > 0f ? new Vector3(length / LengthAtScale1, size, size) : Vector3.one * size;
        }

        // 표시가 켜졌다 꺼졌다 하지 않게: 짧은 튐(공중 0.25초 미만)에는 켜지 않고,
        // 켜진 뒤 예측이 잠깐 끊겨도(경사 요철·원격 빠르기 흔들림) 0.2초는 마지막 자리에 둔다
        const float MarkerMinAir = 0.25f, MarkerHold = 0.2f;
        float markerSeenAt = float.NegativeInfinity;

        void Update()
        {
            TrackVelocity();
            UpdateRollSound();
            if (active) HitLocalPlayers();
            UpdateLandingMarker();
        }

        void UpdateLandingMarker()
        {
            if (landingMarker == null) return;
            bool on = landingMarker.gameObject.activeSelf;
            bool show = false;
            if (active && !OverPit)
            {
                if (TryPredictLanding(out var point, out var normal, out float t) && t > (on ? 0.08f : MarkerMinAir))
                {
                    show = true;
                    markerSeenAt = Time.time;
                    PlaceGhost(landingMarker, point, normal, transform.up, transform.localScale.x, axisLength); // 롤러 축 = 원기둥 충돌체의 로컬 Y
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

        readonly Dictionary<PlayerController, CharacterController> capsules = new Dictionary<PlayerController, CharacterController>();

        // 각 PC가 자기 캐릭터만 판정한다 (매 화면 프레임).
        // ① 지금 위치: 캐릭터 몸통 축에서 물건에 가장 가까운 점 ↔ 물건 겉면 거리 ≤ 몸통 반지름 + 여유
        // ② 지나간 길: 지난 판정 위치 → 지금 위치 선분 ↔ 몸통 축 거리 (틱 사이에 몸을 건너뛴 작은 빠른 물건)
        void HitLocalPlayers()
        {
            Vector3 center = transform.position;
            Vector3 from = hasLastHitPos ? lastHitPos : center;
            lastHitPos = center; hasLastHitPos = true;

            if (OverPit) return; // 낭떠러지로 떨어지는 물건에는 맞지 않는다 (틈을 뛰어넘는 사람·가장자리에 선 사람)
            float speed = velocity.magnitude;
            if (speed <= minHitSpeed) return;
            float size = transform.localScale.x;
            float margin = hitMarginBase + hitMarginPerSize * size - hitInsetPerSize * size; // 음수면 몸이 판정 원기둥 안으로 그만큼 들어와야 맞음
            // 롤러 양 끝(축 방향 끝면)은 가시가 없는 통짜 테두리라 들이지 않는다 (2026-12-11 밸런스 측정: 끝까지 들이면 판정 길이가 7.2 → 6.76m로 짧아짐)
            float halfLength = axisLength > 0f ? axisLength * 0.5f : 0f;
            foreach (var pl in PlayerController.All)
            {
                if (pl == null || !pl.IsLocal || pl.IsDead || pl.IsSeated) continue;
                bool wasStunned = pl.IsStunned;
                // 엎드려도 닿으면 맞는다 (2026-12-11 사용자 결정). 엎드린 몸은 충돌 캡슐이 낮아져 턱에서 튄 롤러 밑으로만 피한다
                if (hits.TryGetValue(pl, out float t) && Time.time - t < 1f) continue;

                if (!capsules.TryGetValue(pl, out var cc) || cc == null) capsules[pl] = cc = pl.GetComponent<CharacterController>();
                float bodyRadius = cc != null ? cc.radius : 0.35f;
                Vector3 mid = pl.transform.position + (cc != null ? cc.center : Vector3.up * 0.9f);
                float halfAxis = cc != null ? Mathf.Max(0f, cc.height * 0.5f - bodyRadius) : 0.55f;
                Vector3 low = mid - Vector3.up * halfAxis, high = mid + Vector3.up * halfAxis;

                // ① 지금 위치
                Vector3 onBody = ClosestOnSegment(low, high, center);
                float distance = float.MaxValue;
                foreach (var c in colliders)
                {
                    if (c == null || !c.enabled) continue;
                    float d = Vector3.Distance(onBody, c.ClosestPoint(onBody));
                    if (d < distance) distance = d;
                }
                float useMargin = margin;
                if (halfLength > 0f && Mathf.Abs(Vector3.Dot(onBody - center, transform.up)) > halfLength - bodyRadius) useMargin = hitMarginBase;
                bool touch = distance <= bodyRadius + useMargin;
                // ② 지나간 길 (한 프레임에 반지름의 절반 넘게 움직였을 때만. 물건을 구로 보고 조금 작게 잡는다)
                if (!touch && (center - from).sqrMagnitude > size * size * 0.0625f)
                {
                    float swept = SegmentDistance(from, center, low, high, out Vector3 onPath, out Vector3 onAxis);
                    if (swept <= size * 0.4f + bodyRadius) { touch = true; distance = Mathf.Max(0f, swept - size * 0.5f); onBody = onAxis; center = onPath; }
                }
                if (!touch) { center = transform.position; continue; }

                // 물건이 이미 지나간 뒤(몸이 물건 중심보다 크기의 1/4 넘게 뒤)면 맞지 않는다. 기절해 쓰러진 사람은 방향 상관없이 맞는다
                Vector3 flat = new Vector3(velocity.x, 0f, velocity.z);
                Vector3 toBody = onBody - center; toBody.y = 0f;
                bool behind = flat.sqrMagnitude > 0.0001f && Vector3.Dot(flat.normalized, toBody) < -0.25f * size;
                center = transform.position;
                if (!wasStunned && behind) continue;

                int result = pl.RollerHit();
                if (result == 0) continue;
                hits[pl] = Time.time;
                GameAudio.PlayAt("sfx_s2_debris_giant", onBody, 0.8f, 1f, null, 5f, 45f); // 쾅 (맞은 PC에서)
                Debug.Log($"[Z7] {name} → {pl.Role} {(result == 1 ? "기절" : "기절 중 또 맞음 → 체크포인트")} (빠르기 {speed:F1}, 크기 {size:F2}, 겉면 거리 {distance:F2}, {(body.isKinematic ? "받은 위치" : "물리 주인")})");
            }
        }

        static Vector3 ClosestOnSegment(Vector3 a, Vector3 b, Vector3 p)
        {
            Vector3 ab = b - a;
            float len = ab.sqrMagnitude;
            return len < 1e-8f ? a : a + ab * Mathf.Clamp01(Vector3.Dot(p - a, ab) / len);
        }

        // 두 선분 사이 가장 가까운 거리와 그 점들 (p: 물건이 지나간 길, q: 몸통 축)
        static float SegmentDistance(Vector3 p1, Vector3 p2, Vector3 q1, Vector3 q2, out Vector3 onP, out Vector3 onQ)
        {
            Vector3 d1 = p2 - p1, d2 = q2 - q1, r = p1 - q1;
            float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
            float s, t;
            if (a <= 1e-8f && e <= 1e-8f) { s = t = 0f; }
            else if (a <= 1e-8f) { s = 0f; t = Mathf.Clamp01(f / e); }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= 1e-8f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else
                {
                    float b = Vector3.Dot(d1, d2), denom = a * e - b * b;
                    s = denom > 1e-8f ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
                }
            }
            onP = p1 + d1 * s; onQ = q1 + d2 * t;
            return Vector3.Distance(onP, onQ);
        }
    }
}
