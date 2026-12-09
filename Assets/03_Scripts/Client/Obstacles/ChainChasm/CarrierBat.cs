using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    // Stage2 Z6 박쥐 (공통 / 레드만 보임 / 블루만 보임은 Visual에 붙은 MagicVisibility로 정한다. 충돌·잡기는 모두에게 같다).
    // 시계 주기(period)마다 둥지에서 출발해 코스 안의 한 사람을 1.2초 동안 따라가며 날아간다. 닿으면 그 사람을 2초 동안 잡아 날라
    // 가까운 그네 위 3m에서 놓아 준다 (사용자 결정 2026-12-02: 시제품대로).
    // - 출발 시각·노릴 사람은 시계와 주기 번호로 정한다 → 두 PC가 같은 순간에 같은 사람을 노린다.
    // - 잡기는 잡힌 사람의 PC가 판정하고 바로 운반을 시작한 뒤 공유 상태에 알린다 → 다른 PC는 같은 운반 경로로 박쥐를 그린다.
    // 출처: 기획자 시제품 Assets/Stage2_Z6/Z6Bat.cs (2026-12-02). 시제품은 Time.time 기준이라 PC마다 달랐다.
    public class CarrierBat : MonoBehaviour
    {
        [SerializeField] ChainChasm course;
        [Tooltip("박쥐 번호 (공유 상태 칸). 0부터")]
        [SerializeField] int index;
        [Tooltip("모델 묶음. 날지 않을 때는 꺼 둔다 (역할별 보임 MagicVisibility도 여기에)")]
        [SerializeField] GameObject visual;
        [SerializeField] Transform leftWing;
        [SerializeField] Transform rightWing;
        [Tooltip("출발 주기 (초)")]
        [SerializeField] float period = 7f;
        [Tooltip("출발 어긋남 (초)")]
        [SerializeField] float phase;
        [Tooltip("잡고 나르는 시간 (초)")]
        [SerializeField] float grabSeconds = 2f;
        [SerializeField] float flightSpeed = 8.5f;
        [Tooltip("출발 뒤 이 시간 동안만 사람을 따라 방향을 튼다 (초)")]
        [SerializeField] float homingSeconds = 1.2f;
        [Tooltip("한 번 나는 최대 시간 (초). 주기보다 짧게")]
        [SerializeField] float maxFlightSeconds = 8f;
        [Tooltip("캐릭터 가슴에서 박쥐 길까지 이 거리 안이면 잡힘 (m)")]
        [SerializeField] float grabRadius = 1.1f;
        [Tooltip("놓아 줄 때 그네 위 높이 (m)")]
        [SerializeField] float dropHeight = 3f;
        [Tooltip("놓아 줄 때 그네 가운데에서 옆으로 (m). 레드 박쥐 -, 그 밖 +")]
        [SerializeField] float dropSide = 0.5f;

        Vector3 home;
        Transform carrier;
        int flightCycle = int.MinValue;
        bool flying;
        Vector3 pos, dir;
        PlayerController target;

        // 내 PC가 막 잡아서 공유 상태 확인을 기다리는 중
        int pendingCycle = int.MinValue;
        Vector3 pendingStart, pendingEnd;
        float pendingOffset, pendingAt;
        int pendingRole = -1;
        PlayerController carried;
        bool carrySounded;

        /// <summary>날아서 사람을 노리는 중 (접근 소리용)</summary>
        public bool IsFlying => flying && visual != null && visual.activeSelf;

        static int Role(PlayerRole r) => r == PlayerRole.A_Red ? 0 : r == PlayerRole.B_Blue ? 1 : -1;

        void Awake()
        {
            home = transform.position;
            var g = new GameObject(name + "_Carry_Anchor");
            carrier = g.transform;
            carrier.SetParent(transform.parent, true);
            if (visual) visual.SetActive(false);
        }

        void OnDestroy()
        {
            Release();
            if (carrier) Destroy(carrier.gameObject);
        }

        void OnDisable() => Release();

        bool TryCurrentGrab(int cycle, out int role, out Vector3 start, out Vector3 end, out float offset)
        {
            role = -1; start = end = Vector3.zero; offset = 0f;
            var s = course != null ? course.State : null;
            if (s != null && s.TryGetGrab(index, out int c, out int r, out var a, out var b, out float o) && c == cycle)
            { role = r; start = a; end = b; offset = o; return true; }
            if (pendingCycle == cycle && Time.time - pendingAt < 1f)
            { role = pendingRole; start = pendingStart; end = pendingEnd; offset = pendingOffset; return true; }
            return false;
        }

        void Update()
        {
            if (course == null) return;
            double now = course.Now;
            double local = now - phase;
            int cycle = (int)System.Math.Floor(local / period);
            float u = (float)(local - (double)cycle * period);

            bool showing = false;
            if (TryCurrentGrab(cycle, out int role, out var start, out var end, out float offset) && u >= offset)
            {
                float k = Mathf.Clamp01((u - offset) / grabSeconds);
                carrier.position = Vector3.Lerp(start, end, Mathf.SmoothStep(0f, 1f, k)) + Vector3.up * (Mathf.Sin(k * Mathf.PI) * 1.2f);
                transform.position = carrier.position + Vector3.up * 2f;
                flying = false;
                showing = k < 1f;
                if (showing && !carrySounded) { carrySounded = true; GameAudio.PlayAt("sfx_s2_bat_grab", transform.position, 0.9f, 1f, null, 4f, 40f); }
                else if (!showing && carrySounded) { carrySounded = false; GameAudio.PlayAt("sfx_s2_bat_release", transform.position, 0.9f, 1f, null, 4f, 40f); }
                // 잡힌 사람이 내 캐릭터면 운반 / 다 날랐으면 놓기
                var victim = PlayerController.FindByRole(role == 0 ? PlayerRole.A_Red : PlayerRole.B_Blue);
                if (carried != null && carried != victim) Release(); // 같은 순간 다른 사람이 먼저 잡혔다 (공유 상태가 우선)
                if (victim != null && victim.IsLocal)
                {
                    if (k < 1f && !victim.IsDead && carried == null && !victim.IsSeated)
                    {
                        carried = victim;
                        carrier.rotation = victim.transform.rotation;
                        victim.SetSeat(carrier, false);
                        // 내 눈에 안 보이는 박쥐였다면 나르는 동안 보여 준다 (무엇에 잡혔는지 알게)
                        if (visual) { var mv = visual.GetComponent<MagicVisibility>(); if (mv) mv.Flash(grabSeconds); }
                    }
                    else if ((k >= 1f || victim.IsDead) && carried == victim) Release();
                }
            }
            else
            {
                carrySounded = false;
                if (carried != null) Release(); // 확인이 안 됐거나(다른 사람이 먼저 잡힘) 주기가 끝남
                if (cycle != flightCycle) StartFlight(cycle);
                if (flying)
                {
                    if (u > Mathf.Min(maxFlightSeconds, period - 0.5f) || pos.z < course.StartZ - 6f) flying = false;
                    else Fly(u, cycle);
                }
                showing = flying;
            }

            if (visual && visual.activeSelf != showing) visual.SetActive(showing);
            if (!showing) transform.position = home;
            float flap = Mathf.Sin(Time.time * 13f) * 25f;
            if (leftWing) leftWing.localRotation = Quaternion.Euler(0f, 0f, -15f - flap);
            if (rightWing) rightWing.localRotation = Quaternion.Euler(0f, 0f, 15f + flap);
        }

        // 주기 시작: 코스 안에 사람이 있으면 출발. 노릴 사람은 주기 번호로 레드·블루를 번갈아 정한다 (없으면 다른 사람)
        void StartFlight(int cycle)
        {
            flightCycle = cycle;
            flying = false;
            target = null;
            var preferred = ((cycle + index) & 1) == 0 ? PlayerRole.A_Red : PlayerRole.B_Blue;
            var a = PlayerController.FindByRole(preferred);
            var b = PlayerController.FindByRole(PlayerController.Other(preferred));
            if (course.InCourse(a)) target = a;
            else if (course.InCourse(b)) target = b;
            if (target == null) return;
            flying = true;
            pos = home;
            dir = (target.transform.position + Vector3.up * 1.2f - home).normalized;
        }

        void Fly(float u, int cycle)
        {
            if (target != null && u < homingSeconds)
                dir = Vector3.RotateTowards(dir, (target.transform.position + Vector3.up * 1.2f - pos).normalized, 1.4f * Time.deltaTime, 0f);
            Vector3 previous = pos;
            pos += dir * flightSpeed * Time.deltaTime;
            transform.position = pos;
            if (dir.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(-dir);
            Vector3 delta = pos - previous;
            // 잡기 판정은 각 PC가 자기 캐릭터만
            foreach (var p in PlayerController.All)
            {
                if (p == null || !course.CanGrab(p)) continue;
                Vector3 chest = p.transform.position + Vector3.up * 1.2f;
                float t = Mathf.Clamp01(Vector3.Dot(chest - previous, delta) / Mathf.Max(delta.sqrMagnitude, 0.0001f));
                if (Vector3.Distance(chest, previous + delta * t) < grabRadius) { Grab(p, cycle, u); break; }
            }
        }

        void Grab(PlayerController p, int cycle, float u)
        {
            int role = Role(p.Role);
            if (role < 0) return;
            var start = p.transform.position;
            var swing = course.NearestSwing(start);
            var end = swing != null
                ? swing.PositionAt(course.Now + grabSeconds + 0.4) + new Vector3(VisibleRedOnly ? -dropSide : dropSide, dropHeight, 0f)
                : start + Vector3.up * dropHeight;
            pendingCycle = cycle; pendingRole = role; pendingStart = start; pendingEnd = end; pendingOffset = u; pendingAt = Time.time;
            course.State?.RequestGrab(index, cycle, role, start, end, u);
            flying = false;
            Debug.Log($"[Z6] 박쥐 {name} → {p.Role} 잡음 (주기 {cycle})");
        }

        bool VisibleRedOnly
        {
            get
            {
                var mv = visual != null ? visual.GetComponent<MagicVisibility>() : null;
                return mv != null && mv.Type == MagicType.Red;
            }
        }

        void Release()
        {
            if (carried == null) return;
            var p = carried;
            carried = null;
            if (p != null && p.Seat == carrier)
            {
                p.SetSeat(null);
                course?.Protect(p);
                Debug.Log($"[Z6] 박쥐 {name} → {p.Role} 놓음");
            }
        }
    }
}
